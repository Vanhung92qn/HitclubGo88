-- V764: the generation-B card games' bots ON (the owner, 2026-12-18: "bot và đám đông cho Hitclub và Go88 y như Sunwin"; the lead's
-- ticket of 2026-12-18; docs/THIET-KE-BOT-GAME-BAI.md §9). Their rows of game.card_bot_settings: Catte 603, Cào Rùa 604, Sâm 2002,
-- Mậu Binh 2004, Liêng 2005, Xì Tố 2007 and Phỏm 2008 — the versions whose bots play their own rules (CardTableModules) and a round at
-- their tables on their wire (CardBotTableTests). Each with the numbers of its family's Sunwin row (V094's defaults, V095, V098), but for
-- bots_per_table: the largest table less the person's seat. It seats as many as Sunwin's 8 (the director stops at a table with no seat
-- free), and the page reads true. And Poker 6, which the generation-B wire reaches as Sunwin's own 6: its row (V111) turned on while no
-- one has saved it (updated_by still the seed's). A row an admin has saved stays as it is, here as everywhere in this migration.
--
-- None for Tiến Lên 2001 or 3001: TienLenBotGame plays Sunwin's 1 alone, its brains no version's rules (a ticket of its own).
--
-- Money never moves here. A bot's coins are its own wallet's (ledger.account kind 1, never below 0, issued by create-bots in the same
-- ledger); it sits only with enough of them, and its moves go the player's way. loss_cap starts a bot's recovery; it bounds nothing.
--
-- Written by 'worker:seed', as V111 and V121: no audit line, and outside the admin's reserve check (CardBotAdmin.SetAsync). At the peak
-- the eight games want 8 × 40 = 320 bots, under the 405 the reserve leaves the card games on both portals (450 bots with a live login, less
-- max(10, 10 %); the lead, 2026-12-18); the director scales every pool down when the bots are fewer.
--
-- Live-safe (LiveMigration): seven rows and one row's flag in a small table the game host reads every two seconds; no trigger on it;
-- nothing a running round holds. Numbered V764 (the lane's range V764–V769).

INSERT INTO game.card_bot_settings (game_id, enabled, bots_per_table, updated_by)
VALUES (603, true, 5, 'worker:seed'),
       (604, true, 8, 'worker:seed'),
       (2002, true, 4, 'worker:seed'),
       (2004, true, 3, 'worker:seed'),
       (2005, true, 8, 'worker:seed'),
       (2007, true, 4, 'worker:seed'),
       (2008, true, 3, 'worker:seed')
ON CONFLICT (game_id) DO NOTHING;

UPDATE game.card_bot_settings
   SET enabled = true, updated_at = now()
 WHERE game_id = 6 AND updated_by = 'worker:seed' AND NOT enabled;
