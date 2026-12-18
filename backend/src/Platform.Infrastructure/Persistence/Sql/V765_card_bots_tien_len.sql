-- V765: Tiến Lên 2001's and 3001's bots ON (the lead's ticket of 2026-12-18, "bot Tiến Lên 2001/3001"; docs/THIET-KE-BOT-GAME-BAI.md §5.1,
-- §9). Their rows of game.card_bot_settings, as V764's for the other generation-B versions: TienLenBotGame now hands every brain the rules
-- of its table — 2001's heavy bombs, 3001's Miền Nam played until every place is taken — and its bots play a round at those tables on their
-- wire (CardBotTableTests). The columns' defaults (V094's, V095's), but for bots_per_table: the largest table, 4, less the person's seat.
-- A row an admin has saved stays as it is: ON CONFLICT DO NOTHING.
--
-- Money never moves here. A bot's coins are its own wallet's (ledger.account kind 1, never below 0, issued by create-bots in the same
-- ledger); it sits only with enough of them, and its moves go the player's way. loss_cap starts a bot's recovery; it bounds nothing.
--
-- Written by 'worker:seed', as V764: no audit line, and outside the admin's reserve check (CardBotAdmin.SetAsync). At the peak the ten
-- games on want V764's 320 bots + these two games' 2 × 40 = 400, under the 405 the reserve leaves the card games on both portals (450 bots
-- with a live login, less max(10, 10 %)); the director scales every pool down when the bots are fewer.
--
-- Live-safe (LiveMigration): two rows in a small table the game host reads every two seconds; no trigger on it; nothing a running round
-- holds. Numbered V765 (the lane's range V764–V769).

INSERT INTO game.card_bot_settings (game_id, enabled, bots_per_table, updated_by)
VALUES (2001, true, 3, 'worker:seed'),
       (3001, true, 3, 'worker:seed')
ON CONFLICT (game_id) DO NOTHING;
