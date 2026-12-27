-- Plinko (608) is played spin by spin, each by its own player: nothing drives it, and it has no round to look at (V890 gives it neither a
-- lease nor a round table). The deploy's game probe and the admin's games page ask game.session_game which games are so; without its row an
-- open Plinko is "driven by nobody": the probe ends the deploy red, and the page shows the game as not running.
-- V846: the lead's own number; EF 20261228180000.
--
-- Live: one row of a reference table.

INSERT INTO game.session_game (game_id) VALUES (608);
