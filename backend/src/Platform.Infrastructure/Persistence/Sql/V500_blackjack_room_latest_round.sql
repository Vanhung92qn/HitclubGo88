-- V500: a Blackjack room remembers its newest round (docs/THIET-KE-VONG-DOI-DU-LIEU.md section 8 #1).
--
-- The driver's and the narrator's look at the rooms (BlackjackRoundStore.LookAtRoomsAsync) found each room's newest round with a LATERAL
-- "ORDER BY id DESC LIMIT 1". The planner cannot see which room a LATERAL asks for, and with every round of the game in room 0 it walked
-- blackjack_round backwards by its primary key for each of the eleven empty rooms: 615 ms and 1,188,892 buffers a look, about three
-- looks a second on production (EXPLAIN ANALYZE, 2026-11-25), most of PostgreSQL's two busy cores. The index that serves the question
-- (ix_blackjack_round_room) was there; the planner did not take it. The room now holds the id, written in the statement that opens the
-- round, and the look reads the round by its primary key.
--
-- No foreign key, on purpose: ledger compaction (P7b, kind 14) may delete a room's newest round once it ended 30 days ago and is not the
-- game's newest. The look joins the round LEFT: an id it cannot find reads as "no round" - what the walk read for that room as well.
ALTER TABLE game.blackjack_room ADD COLUMN latest_round_id bigint;

UPDATE game.blackjack_room AS r
   SET latest_round_id = m.id
  FROM (SELECT o.game_id, o.room, max(o.id) AS id FROM game.blackjack_round AS o GROUP BY o.game_id, o.room) AS m
 WHERE m.game_id = r.game_id AND m.room = r.room;

GRANT UPDATE (latest_round_id) ON game.blackjack_room TO platform_app;
