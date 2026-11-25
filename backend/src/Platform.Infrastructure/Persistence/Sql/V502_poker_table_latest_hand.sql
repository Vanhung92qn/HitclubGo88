-- V502: a Poker AOF table remembers its newest hand (docs/THIET-KE-VONG-DOI-DU-LIEU.md section 8 #2b), as a Blackjack room (V500) and a
-- Xì Dách table (V501) remember their newest round.
--
-- The driver's look at the tables (PokerTableStore.LookAsync, every 200 ms) found each open table's newest hand with a LATERAL
-- "ORDER BY id DESC LIMIT 1" - the shape that walked the whole round table on production for Blackjack and Xì Dách, because the planner
-- cannot see which table a LATERAL asks for. Production had 23 hands on 2026-11-25, so it costs nothing yet; ledger compaction does not
-- take Poker AOF's hands (kinds 27 and 31 are not compacted), so they only grow, and every table with no hand of its own would walk them all.
-- The table now holds the id, written where the hand is dealt, and the look reads the hand by its primary key.
--
-- No foreign key: the look joins the hand LEFT, so a hand some later clean-up deletes reads as "no hand", as the walk would.
ALTER TABLE game.poker_table ADD COLUMN latest_hand_id bigint;

-- Only open tables: the table's assert trigger (V310) lets a closed table change no more, and the look reads only open tables.
UPDATE game.poker_table AS t
   SET latest_hand_id = m.id
  FROM (SELECT h.table_id, max(h.id) AS id FROM game.poker_hand AS h GROUP BY h.table_id) AS m
 WHERE m.table_id = t.id AND t.status = 1;

GRANT UPDATE (latest_hand_id) ON game.poker_table TO platform_app;
