-- Khủng Long (633), a Ktek slot v3 of the Hitclub + Go88 line and the fifth version of the cc30 slot family
-- (docs/cong/go88/THIET-KE-SLOT-KHUNG-LONG.md, docs/cong/go88/HOP-DONG-KHUNG-LONG.md). V1070: chat 49's own number;
-- EF 20261229090000.
--
-- The family's tables carry it as they are (V280, V281, V282, V283, V961, V962, V963, V1000): a session is a paid spin with
-- its whole cascade and the free spins it may open, a step is a row, the compaction takes a session over 30 days and keeps
-- its pops. Nothing new is created here; no row of 633 can exist before this, because its switch does not exist yet.
--
-- 🔴 New here, and new to the family: a version with NO JACKPOT AT ALL. It writes no row to game.cc30_slot_pool, and that is
-- deliberate, not forgotten - the client of 9809 has no jackpot class, no JP_NAMES, an empty "trialJpl" in every recorded
-- step, and both portals' captured lobby give it jackPotType "" with no mucCuocJackpots (docs/cong/go88/
-- THIET-KE-SLOT-KHUNG-LONG.md section 6). Games.Slots.KhungLong.KhungLongGame.Jackpots is JackpotLadder.None, and the family
-- layer was made to survive that in commit f32faba9d: a version has a lobby tile when it has a pool to show there and only
-- then (Cc30LobbyTilesTests), the session store loops over a version's pools and so touches none, and the REST history of
-- its jackpot is an empty page. A row inserted here by mistake would be a pool nothing ever pays out of.
--
-- Also new here:
--   * its switch, CLOSED: an operator opens it (game-switch 633 open). No lease: nothing drives a session, each player's own
--     spin does, so game.session_game carries it for the deploy's probe and the admin (GameStatusCoverageTests).
--
-- Live: two rows of two reference tables, no lock a running session holds past its transaction.

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED, and the game served by each player's own session.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (633, false, now(), 'migration V1070', 'Khung Long is brought in closed: it opens with game-switch 633 open');

INSERT INTO game.session_game (game_id) VALUES (633);
