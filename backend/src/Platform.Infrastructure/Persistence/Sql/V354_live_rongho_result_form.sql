-- Live core lane (docs/THIET-KE-LIVE.md §4.3): Rồng Hổ C5 (320) keeps its results in ONE form, the winning gate alone. V354; it
-- applies after V353 by its stamp (20261112170100). No money here, and none rests on these rows: the live money tables come after.
--
-- The live result frame (104) names the winning gate alone ("dragon"); the history of a connection's initial state (100) names it
-- with the two cards ("dragon-s1v10:s1v9"). The result is written once, so until the feed kept the gate alone from both paths
-- (C5Results), the mirror held either form — whichever path saw a round first — and every round seen by both read as a second
-- result in game.live_round_conflict: 40 rows on prod by 2026-11-12 08:33, all with the same winner. The history's rows are
-- rewritten to the gate alone (what the upstream sent stays verbatim in result, the jsonb column), and the conflicts that were
-- only the two forms of one winner are dropped. A string whose gate is not one of the four is left as it is, for a person to see.
--
-- The write-once trigger (V353) refuses this rewrite, as it must every other: it is off for this one UPDATE only, inside the
-- migration's own transaction — if anything here fails, it was never off.

ALTER TABLE game.live_round DISABLE TRIGGER trg_live_round_assert_result_once;

UPDATE game.live_round AS r
   SET result_raw = split_part(r.result_raw, '-', 1)
 WHERE r.game_id = 320
   AND r.phase = 2
   AND strpos(r.result_raw, '-') > 0
   AND split_part(r.result_raw, '-', 1) IN ('dragon', 'tiger', 'tie', 'suited_tie');

ALTER TABLE game.live_round ENABLE TRIGGER trg_live_round_assert_result_once;

DELETE FROM game.live_round_conflict AS c
 WHERE c.game_id = 320
   AND split_part(c.stored_raw, '-', 1) = split_part(c.incoming_raw, '-', 1);
