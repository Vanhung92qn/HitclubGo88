-- The slow half of V587 (Live đời B, step L2a: docs/cong/THIET-KE-LIVE-DOI-B.md §2.3), stamp 20261214041000, in a transaction of its
-- own: VALIDATE reads the rows already there under SHARE UPDATE EXCLUSIVE — the feeds go on writing rounds, the hosts bets and tips (V227
-- is the same half of V226, V059 of V050). Every row there was written under V450's lists, which V587's only widen, so none can fail;
-- the scan is the price of CHECKs the catalog calls valid (the lead, 2026-12-14: on Sunwin about half a million rows in each of the two
-- large tables, growing day and night).
ALTER TABLE game.live_round VALIDATE CONSTRAINT ck_live_round_game;
ALTER TABLE game.live_video_token VALIDATE CONSTRAINT ck_live_video_token_game;
ALTER TABLE game.live_bet_round VALIDATE CONSTRAINT ck_live_bet_round_game;
ALTER TABLE game.live_tip VALIDATE CONSTRAINT ck_live_tip_game;
