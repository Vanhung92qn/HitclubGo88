-- The card-game bots' full admin (docs/THIET-KE-BOT-GAME-BAI.md §9 step 8, §7.1, §7.2):
--   * the order of the labels a deal bias favours, per card game: four ranks 0–4, the higher steered the better. The
--     defaults are the order until now — TEST 3 > BOT 2 > VIP and everybody else 0 — so a row of before, and a game with
--     no row, rank as they did. The page offers "TEST trước" (3/2/0/0), "BOT trước" (2/3/0/0) and any ranks ("Tuỳ
--     chỉnh": the one place a VIP may rank above a user). The game host reads them with the bias, every two seconds.
--   * what the bots' page reads to show the bots at work — the open sittings, their tables, the rounds played since each
--     sat down, and today's money at each game — as read-only columns to backoffice_app: no card, no address, no device.

ALTER TABLE game.card_deal_bias
    ADD COLUMN rank_test  smallint NOT NULL DEFAULT 3,
    ADD COLUMN rank_bot   smallint NOT NULL DEFAULT 2,
    ADD COLUMN rank_vip   smallint NOT NULL DEFAULT 0,
    ADD COLUMN rank_other smallint NOT NULL DEFAULT 0;

ALTER TABLE game.card_deal_bias
    ADD CONSTRAINT ck_card_deal_bias_ranks CHECK (
        rank_test BETWEEN 0 AND 4 AND rank_bot BETWEEN 0 AND 4 AND rank_vip BETWEEN 0 AND 4 AND rank_other BETWEEN 0 AND 4);

GRANT INSERT (rank_test, rank_bot, rank_vip, rank_other) ON game.card_deal_bias TO backoffice_app;
GRANT UPDATE (rank_test, rank_bot, rank_vip, rank_other) ON game.card_deal_bias TO backoffice_app;

GRANT SELECT (id, game_id, stake, seats) ON game.card_table TO backoffice_app;
GRANT SELECT (table_id, seat, player_id, seated_at, left_at) ON game.card_seat TO backoffice_app;
GRANT SELECT (table_id, game_id, held_at, ended_at) ON game.card_round TO backoffice_app;
GRANT SELECT (rake) ON game.card_round_seat TO backoffice_app;
