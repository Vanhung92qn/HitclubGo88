-- Xì Tố's bots (docs/THIET-KE-BOT-GAME-BAI.md §5.7): its row among the card bots' settings, OFF, with the defaults every game
-- has. V094 gave a row to the card games known then; the admin page lists the rows there are, so a game with none cannot be
-- switched on there, and a bot sits down only at a game with a row that says so. Turning it on is an operator's act.
--
-- Live: one new row in a small table the game host reads every two seconds; no lock a running round holds. Numbered V121 (the
-- Xì Tố lane's range V120–V129). A row the admin route made meanwhile stays as it is.

INSERT INTO game.card_bot_settings (game_id, updated_by)
VALUES (7, 'worker:seed')
ON CONFLICT (game_id) DO NOTHING;
