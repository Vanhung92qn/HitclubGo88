-- Live đời B lane, step L2a (docs/cong/THIET-KE-LIVE-DOI-B.md §2.3, §4; the portal lead and the lead approved the plan 2026-12-14).
-- Two more games run on the Live money layer (CLAUDE.md "Ngoại lệ — bản Live"): Live Tài Xỉu and Live Xóc Đĩa of the gen-B clients
-- (Hitclub, Go88: lobby ids 10110 / 10109, `vgmn_110` / `vgmn_109`), whose Dealer rounds come from the HITCLUB live source. Their
-- canonical ids are 2305 and 2306: 2000 + the gid of Sunwin's nearest version (305, 306), as docs/cong/README.md §5 lays down.
-- V587: the lane's number from the lead; its stamp (20261214040000, the lane's block) sorts after every stamp main had when it was
-- written (20261214001000, V573's).
--
-- On EVERY database, Sunwin's too: the migrations are one for all portals (CLAUDE.md §9). Nothing writes a 2305 / 2306 row yet: no
-- source feeds them (step L3), no rules are registered (step L2b), and their switches come in CLOSED.
--
-- As V450, the four CHECKs that admit only the live gids widen, once. Not widened: the jackpot share-out tables
-- (ck_live_jackpot_pop_game, ck_live_guest_close_game) — LiveGameListTests holds them to the games whose rules pay a jackpot, and these
-- two pay none until their jackpot step (L5, a migration of its own); nor the upstream-pop history of Sunwin (ck_live_sunwin_pop_game). The relay's
-- Volta tables keep their own two games.
--
-- No backfill: no row is updated, so no trigger of these tables runs. Each CHECK is dropped and added back NOT VALID, which reads no
-- row: the lock is held for a moment, not for a scan. On Sunwin live_round and live_bet_round hold about half a million rows each and
-- grow day and night (the lead counted, 2026-12-14). V588 validates the four in a migration, and so a transaction, of its own, under
-- SHARE UPDATE EXCLUSIVE (writes go on), as V227 does for V226 and V059 for V050. Meanwhile a NOT VALID CHECK holds every row written:
-- only the rows already there wait for V588's scan. The migrator waits for each lock no longer than its lock timeout before it gives way
-- and tries again (LiveMigration).

-- The Dealer's round mirror (V352 → V353 → V450).
ALTER TABLE game.live_round DROP CONSTRAINT ck_live_round_game;
ALTER TABLE game.live_round
    ADD CONSTRAINT ck_live_round_game CHECK (game_id IN (305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435, 2305, 2306)) NOT VALID;

-- The video tickets (V351 → V353 → V450): the live games and Sunwin's 316, as before. The two new games show no video (the plan's §6
-- question 2), but the list is the live games' one list: LiveGameListTests holds the four CHECKs to it.
ALTER TABLE game.live_video_token DROP CONSTRAINT ck_live_video_token_game;
ALTER TABLE game.live_video_token
    ADD CONSTRAINT ck_live_video_token_game CHECK (game_id IN (305, 306, 313, 316, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435, 2305, 2306)) NOT VALID;

-- Our rounds on the Dealer's (V356 → V450): the money layer.
ALTER TABLE game.live_bet_round DROP CONSTRAINT ck_live_bet_round_game;
ALTER TABLE game.live_bet_round
    ADD CONSTRAINT ck_live_bet_round_game CHECK (game_id IN (305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435, 2305, 2306)) NOT VALID;

-- The players' tips to the Dealer (V385 → V450).
ALTER TABLE game.live_tip DROP CONSTRAINT ck_live_tip_game;
ALTER TABLE game.live_tip
    ADD CONSTRAINT ck_live_tip_game CHECK (game_id IN (305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435, 2305, 2306)) NOT VALID;

-- The two games' lease rows and their switches, CLOSED, as V450 brought its four: an operator opens each (game-switch <gid> open), and
-- not before the plan's step L5 (the jackpot of the rules images) is done.
INSERT INTO game.lease (game_id) VALUES (2305), (2306);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
SELECT g.game_id, false, now(), 'migration V587', 'The gen-B live game is brought in closed: it opens with game-switch ' || g.game_id || ' open'
  FROM (VALUES (2305), (2306)) AS g(game_id);

-- Privileges: unchanged. The tables' grants are V351's, V352's, V356's and V385's, whatever the game.
