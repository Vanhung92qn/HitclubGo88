-- Poker's bots (docs/THIET-KE-BOT-GAME-BAI.md §5.6): the game's row of bot settings, which V094 could not seed, Poker coming after it.
-- Off, as every game's row starts: the owner turns its bots on in the admin's page. Their chips are 60 to 200 stakes, 30 to 100 big
-- blinds (the owner, 2026-11-02): Poker plays better deep, and the common 20 to 60 would come up against the table's own least of 40.
-- Live-safe (LiveMigration): one row of a small table, written behind the deals; nothing a running round holds. A row the admin's page
-- has made already stays as it is.

INSERT INTO game.card_bot_settings (game_id, buy_in_min_stakes, buy_in_max_stakes, updated_by)
VALUES (6, 60, 200, 'worker:seed')
ON CONFLICT (game_id) DO NOTHING;
