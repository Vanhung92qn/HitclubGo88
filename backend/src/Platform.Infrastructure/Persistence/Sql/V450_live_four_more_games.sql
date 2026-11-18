-- Live core lane, live-core-10 (Đợt Live 2; the owner, 2026-11-18: the new games plug straight into the core). Four more games run
-- on the Live money layer exactly as the nine before them (docs/THIET-KE-LIVE.md §1, CLAUDE.md "Ngoại lệ — bản Live"): Volta 313
-- and Volta S 325 (virtual football, sb21.net), Baccarat Long Bảo C5 328 (table 77779) and Roulette C5 435 (table 77886). Their
-- money path, C5 shell, video tickets, chat and tips are the core's as they are.
--
-- The one piece the games share in the database is its list of the live games: four tables admit only the nine gids. It is widened
-- HERE, once, in the core. Three lanes each dropping and re-adding the same list would let the later merge silently drop the gid
-- of the lane merged before it.
--
-- Not widened: the jackpot share-out and the upstream-pop history (ck_live_jackpot_pop_game, ck_live_guest_close_game,
-- ck_live_sunwin_pop_game). None of the four pays a jackpot: 325's is shown, never paid.
--
-- Each CHECK is dropped and added back in one transaction: a short scan of the table under its lock, which the migrator waits for
-- no longer than its lock timeout before it gives way and tries again (LiveMigration).

-- The Dealer's round mirror (V352, widened by V353).
ALTER TABLE game.live_round DROP CONSTRAINT ck_live_round_game;
ALTER TABLE game.live_round
    ADD CONSTRAINT ck_live_round_game CHECK (game_id IN (305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435));

-- The video tickets (V351, widened by V353): the live games and Sunwin's 316, as before.
ALTER TABLE game.live_video_token DROP CONSTRAINT ck_live_video_token_game;
ALTER TABLE game.live_video_token
    ADD CONSTRAINT ck_live_video_token_game CHECK (game_id IN (305, 306, 313, 316, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435));

-- Our rounds on the Dealer's (V356): the money layer.
ALTER TABLE game.live_bet_round DROP CONSTRAINT ck_live_bet_round_game;
ALTER TABLE game.live_bet_round
    ADD CONSTRAINT ck_live_bet_round_game CHECK (game_id IN (305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435));

-- The players' tips to the Dealer (V385).
ALTER TABLE game.live_tip DROP CONSTRAINT ck_live_tip_game;
ALTER TABLE game.live_tip
    ADD CONSTRAINT ck_live_tip_game CHECK (game_id IN (305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435));

-- The four games' lease rows and their switches, CLOSED, as V356 brought the nine: an operator opens each (game-switch <gid> open).
INSERT INTO game.lease (game_id) VALUES (313), (325), (328), (435);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
SELECT g.game_id, false, now(), 'migration V450', 'The live game is brought in closed: it opens with game-switch ' || g.game_id || ' open'
  FROM (VALUES (313), (325), (328), (435)) AS g(game_id);

-- Privileges: unchanged. The tables' grants are V351's, V352's, V356's and V385's, whatever the game.
